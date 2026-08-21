using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Text;
using System.Web.Script.Serialization;

namespace Aerial
{
    public class AerialContext
    {
        static IdAsset[] cachedEntities;
        static List<Asset> cachedPlaylist;
        public static string LastError { get; private set; }

        public static void SetLastError(string message)
        {
            LastError = message;
        }

        public static List<Asset> GetMovies()
        {
            var urls = GetAllEntries();
            return FilterEntries(urls);
        }

        public static List<Asset> GetAllMovies()
        {
            if (GetAllEntries() == null) { return new List<Asset>(); }
            return GetAllEntries().SelectMany(s => s.assets).ToList();
        }

        private static List<Asset> FilterEntries(IdAsset[] urls)
        {
            if (urls == null) { return new List<Asset>(); }

            var time = (DateTime.Now.Hour < 6 || DateTime.Now.Hour > 19) ? "night" : "day";
            var ran = new Random();
            var settings = new RegSettings();
            var all = urls.SelectMany(s => s.assets)
                .Where(t => !string.IsNullOrEmpty(t.url))
                .ToList();

            List<Asset> links = all
                .Where(t => AssetSelected(t, settings))
                .OrderBy(t => ran.Next())
                .OrderByDescending(t => settings.UseTimeOfDay && t.timeOfDay == time)
                .ToList();

            if (links.Count == 0)
            {
                if (HasChosenMovies(settings))
                    return new List<Asset>();
                links = all;
            }

            if (settings.MultiMonitorMode == RegSettings.MultiMonitorModeEnum.DifferentVideos)
                return links;

            if (cachedPlaylist == null)
                cachedPlaylist = links;

            return cachedPlaylist;
        }

        public static void ResetCachedPlaylist()
        {
            cachedEntities = null;
            cachedPlaylist = null;
        }

        public static IdAsset[] GetAllEntries()
        {
            if (cachedEntities != null) return cachedEntities;

            var settings = new RegSettings();
            var aerialUrl = settings.JsonURL;
            if (string.IsNullOrWhiteSpace(aerialUrl))
                aerialUrl = AerialGlobalVars.appleVideosURI;
#if OFFLINE
            aerialUrl = "http://BOGUS/entries.json";
#endif

            var fetchUrl = StripUrlMarker(aerialUrl);
            var prefer4K = settings.Prefer4K || Prefer4KFromUrl(aerialUrl);
            LastError = null;

            string entries = TryReadCatalogCache(fetchUrl);
            if (entries != null)
            {
                try
                {
                    cachedEntities = ParseEntries(entries, prefer4K);
                    return cachedEntities;
                }
                catch (Exception ex)
                {
                    LastError = "Cache parse failed: " + ex.Message;
                    TryDeleteCatalogCache(fetchUrl);
                }
            }

            try
            {
                entries = DownloadCatalog(fetchUrl);
                cachedEntities = ParseEntries(entries, prefer4K);
                try { File.WriteAllText(CatalogCachePath(fetchUrl), entries, Encoding.UTF8); } catch { }
                return cachedEntities;
            }
            catch (Exception ex)
            {
                LastError = "Download failed: " + ex.Message;
            }

            try
            {
                entries = ReadEmbeddedEntries();
                cachedEntities = ParseEntries(entries, prefer4K);
                LastError = (LastError ?? "") + " Using embedded video list.";
                return cachedEntities;
            }
            catch (Exception ex)
            {
                LastError = (LastError ?? "Unknown error") + " | Embedded fallback failed: " + ex.Message;
                return null;
            }
        }

        private static string CatalogCachePath(string fetchUrl)
        {
            var name = Path.GetFileName(fetchUrl);
            if (name.EndsWith(".tar", StringComparison.OrdinalIgnoreCase))
                name = Path.GetFileNameWithoutExtension(name) + ".entries.json";
            return Path.Combine(Caching.CacheFolder, name);
        }

        private static string TryReadCatalogCache(string fetchUrl)
        {
            try
            {
                var path = CatalogCachePath(fetchUrl);
                if (!File.Exists(path))
                    return null;
                var text = File.ReadAllText(path);
                if (string.IsNullOrWhiteSpace(text) || text.TrimStart().StartsWith("<"))
                    return null;
                if (IsBrokenTvos11Catalog(text))
                {
                    File.Delete(path);
                    return null;
                }
                return text;
            }
            catch
            {
                return null;
            }
        }

        private static void TryDeleteCatalogCache(string fetchUrl)
        {
            try
            {
                var path = CatalogCachePath(fetchUrl);
                if (File.Exists(path))
                    File.Delete(path);
            }
            catch { }
        }

        private static bool IsBrokenTvos11Catalog(string entries)
        {
            return entries.IndexOf("Aerials/2x/Videos/", StringComparison.OrdinalIgnoreCase) >= 0
                && entries.IndexOf("url-1080-H264", StringComparison.OrdinalIgnoreCase) < 0;
        }

        private static string DownloadCatalog(string url)
        {
            if (url.EndsWith(".tar", StringComparison.OrdinalIgnoreCase))
            {
                var bytes = DownloadBytes(url);
                return TarHelper.ExtractFileText(bytes, "entries.json");
            }
            return DownloadString(url);
        }

        private static byte[] DownloadBytes(string url)
        {
            var request = (HttpWebRequest)WebRequest.Create(url);
            request.Method = "GET";
            request.UserAgent = "AerialScreenSaver/1.0";
            request.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate;
            request.Timeout = 120000;
            request.ReadWriteTimeout = 120000;

            using (var response = (HttpWebResponse)request.GetResponse())
            using (var stream = response.GetResponseStream())
            using (var ms = new MemoryStream())
            {
                stream.CopyTo(ms);
                return ms.ToArray();
            }
        }

        private static string DownloadString(string url)
        {
            var request = (HttpWebRequest)WebRequest.Create(url);
            request.Method = "GET";
            request.UserAgent = "AerialScreenSaver/1.0";
            request.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate;
            request.Timeout = 60000;
            request.ReadWriteTimeout = 60000;

            using (var response = (HttpWebResponse)request.GetResponse())
            using (var stream = response.GetResponseStream())
            using (var reader = new StreamReader(stream, Encoding.UTF8))
            {
                return reader.ReadToEnd();
            }
        }

        private static string ReadEmbeddedEntries()
        {
            var assembly = Assembly.GetExecutingAssembly();
            using (var stream = assembly.GetManifestResourceStream("Aerial.Resources.entries.json"))
            {
                if (stream == null)
                    throw new InvalidOperationException("Embedded entries.json missing");
                using (var reader = new StreamReader(stream, Encoding.UTF8))
                    return reader.ReadToEnd();
            }
        }

        internal static IdAsset[] ParseEntries(string entries, bool prefer4K)
        {
            var trimmed = entries.TrimStart();
            var serializer = new JavaScriptSerializer();
            serializer.MaxJsonLength = int.MaxValue;

            if (trimmed.StartsWith("["))
            {
                var arr = serializer.DeserializeObject(entries) as object[];
                if (arr != null && arr.Length > 0)
                {
                    var first = ToStringDictionary(arr[0]);
                    if (first != null && first.ContainsKey("src"))
                        return ParseAssetList(arr, prefer4K);
                    if (first != null && first.ContainsKey("assets"))
                        return serializer.Deserialize<IdAsset[]>(entries);
                    if (first != null && (first.ContainsKey("url") || first.ContainsKey("url-1080-H264") || first.ContainsKey("url-1080-SDR")))
                        return ParseAssetList(arr, prefer4K);
                }
                return serializer.Deserialize<IdAsset[]>(entries);
            }

            var rootObj = serializer.DeserializeObject(entries);
            var root = rootObj as Dictionary<string, object>;
            if (root == null)
                throw new InvalidOperationException("Unrecognized aerial entries format");

            if (!root.ContainsKey("assets"))
                throw new InvalidOperationException("Missing assets array");

            var assetsEnum = AsObjectEnumerable(root["assets"]);
            if (assetsEnum == null)
                throw new InvalidOperationException("Assets node is not an array");

            return WrapAssets(ParseAssetEnumerable(assetsEnum, prefer4K));
        }

        private static IdAsset[] ParseAssetList(object[] arr, bool prefer4K)
        {
            return WrapAssets(ParseAssetEnumerable(arr, prefer4K));
        }

        private static IdAsset[] WrapAssets(List<Asset> assets)
        {
            if (assets.Count == 0)
                throw new InvalidOperationException("No playable video URLs found in JSON");

            return new[]
            {
                new IdAsset
                {
                    id = "sylvan",
                    assets = assets.ToArray()
                }
            };
        }

        private static List<Asset> ParseAssetEnumerable(IEnumerable assetsEnum, bool prefer4K)
        {
            var assets = new List<Asset>();
            foreach (object raw in assetsEnum)
            {
                var item = ToStringDictionary(raw);
                if (item == null)
                    continue;
                var asset = MapAsset(item, prefer4K);
                if (!string.IsNullOrEmpty(asset.url))
                    assets.Add(asset);
            }
            return assets;
        }

        private static IEnumerable AsObjectEnumerable(object value)
        {
            if (value == null || value is string)
                return null;

            var list = value as ArrayList;
            if (list != null)
                return list;

            var array = value as object[];
            if (array != null)
                return array;

            var enumerable = value as IEnumerable;
            if (enumerable != null)
                return enumerable;

            return null;
        }

        private static Dictionary<string, object> ToStringDictionary(object raw)
        {
            var dict = raw as Dictionary<string, object>;
            if (dict != null)
                return dict;

            var hashtable = raw as Hashtable;
            if (hashtable == null)
                return null;

            var converted = new Dictionary<string, object>();
            foreach (DictionaryEntry entry in hashtable)
            {
                if (entry.Key != null)
                    converted[entry.Key.ToString()] = entry.Value;
            }
            return converted;
        }

        private static Asset MapAsset(Dictionary<string, object> item, bool prefer4K)
        {
            string url = null;
            if (prefer4K)
            {
                url = GetString(item, "url-4K-SDR")
                    ?? GetString(item, "url-1080-H264")
                    ?? GetString(item, "url-1080-SDR");
            }
            else
            {
                url = GetString(item, "url-1080-H264")
                    ?? GetString(item, "url-1080-SDR")
                    ?? GetString(item, "url-4K-SDR");
            }

            if (string.IsNullOrEmpty(url) && item.ContainsKey("src"))
            {
                var src = ToStringDictionary(item["src"]);
                if (src != null)
                {
                    if (prefer4K)
                        url = GetString(src, "H2654k") ?? GetString(src, "H2641080p") ?? GetString(src, "H2651080p");
                    else
                        url = GetString(src, "H2641080p") ?? GetString(src, "H2651080p") ?? GetString(src, "H2654k");
                }
            }

            if (string.IsNullOrEmpty(url))
                url = GetString(item, "url");

            return new Asset
            {
                id = GetString(item, "id"),
                accessibilityLabel = GetString(item, "accessibilityLabel") ?? GetString(item, "name") ?? "Unknown",
                url = url,
                type = GetString(item, "type") ?? "video",
                timeOfDay = GetString(item, "timeOfDay") ?? "day"
            };
        }

        private static string GetString(Dictionary<string, object> item, string key)
        {
            object value;
            if (!item.TryGetValue(key, out value) || value == null)
                return null;
            return value.ToString();
        }

        private static string StripUrlMarker(string url)
        {
            if (string.IsNullOrEmpty(url))
                return url;
            int marker = url.IndexOfAny(new[] { '?', '#' });
            return marker >= 0 ? url.Substring(0, marker) : url;
        }

        private static bool Prefer4KFromUrl(string aerialUrl)
        {
            if (string.IsNullOrEmpty(aerialUrl))
                return false;
            return aerialUrl.IndexOf("res=4k", StringComparison.OrdinalIgnoreCase) >= 0
                || string.Equals(aerialUrl, AerialGlobalVars.applefourKVideoURI, StringComparison.OrdinalIgnoreCase);
        }

        private static bool HasChosenMovies(RegSettings settings)
        {
            if (settings == null || string.IsNullOrEmpty(settings.ChosenMovies))
                return false;
            return settings.ChosenMovies.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries).Length > 0;
        }

        private static bool AssetSelected(Asset a, RegSettings settings)
        {
            if (settings == null)
                settings = new RegSettings();

            if (!HasChosenMovies(settings))
                return true;

            var selected = settings.ChosenMovies.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries);
            foreach (var entry in selected)
            {
                var id = GetIdFromTimeAndIdNumbered(entry);
                if (!string.IsNullOrEmpty(a.id) &&
                    !string.Equals(id, "NO ID IN STRING", StringComparison.Ordinal) &&
                    string.Equals(id, a.id, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }

                if (entry.IndexOf("(" + a.id + ")", StringComparison.OrdinalIgnoreCase) >= 0)
                    return true;

                if (!string.IsNullOrEmpty(a.TimeAndIdNumbered()) &&
                    entry.EndsWith(a.TimeAndIdNumbered(), StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            return false;
        }

        public static string GetIdFromTimeAndIdNumbered(string TimeAndId)
        {
            var splitString = TimeAndId.Split('(', ')');

            if (splitString.Length > 1)
            {
                return splitString[1].Trim();
            }
            else
            {
                return "NO ID IN STRING";
            }
        }
    }

    public class IdAsset
    {
        public string id;
        public Asset[] assets;
    }

    public class Asset : IComparable<Asset>
    {
        public string url;
        public string accessibilityLabel;
        public string type;
        public string id;
        public string timeOfDay;

        [NonSerialized]
        internal int numeric = 0;

        public override string ToString()
        {
            return accessibilityLabel + (numeric == 0 ? "" : " " + numeric) + " " + timeOfDay + "";
        }
        public string ShortName()
        {
            return accessibilityLabel + " — " + timeOfDay;
        }
        public string ToFullName()
        {
            return accessibilityLabel + " — " + timeOfDay + " (" + id + ")";
        }
        public string TimeNumbered()
        {
            return timeOfDay + (numeric == 0 ? "" : " " + numeric);
        }

        public string TimeAndIdNumbered()
        {
            return timeOfDay + (numeric == 0 ? "" : " " + numeric) + " (" + id + ")";
        }

        public int CompareTo(Asset other)
        {
            if (other == null) return 1;
            if (other == this) return 0;
            return NativeMethods.StrCmpLogicalW(ToFullName(), other.ToFullName());
        }
    }
}
