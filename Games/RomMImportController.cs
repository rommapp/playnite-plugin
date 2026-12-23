using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Playnite.SDK;
using Playnite.SDK.Models;
using Playnite.SDK.Plugins;
using RomM.Models.RomM.Collection;
using RomM.Models.RomM.Platform;
using RomM.Models.RomM.Rom;
using RomM.Settings;
using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using System.Web;

namespace RomM.Games
{
    class RomMImportController
    {
        private readonly RomM _plugin;
        public ILogger Logger => LogManager.GetLogger();

        public RomMImportController(RomM plugin)
        {
            _plugin = plugin;
        }

        public List<Game> Import(LibraryImportGamesArgs args)
        {
            // Only block servers we can positively identify as older than 4.9. Dev/non-numeric
            // versions and pre-release suffixes are treated as compatible (see RomMServerVersion).
            if (!RomMServerVersion.SupportsImport(_plugin.Settings.ServerVersion))
            {
                _plugin.Playnite.Notifications.Add(_plugin.Id.ToString(), "RomM Server 4.9 or later required to import ROMs!", NotificationType.Error);
                return new List<Game>();
            }

            IList<RomMPlatform> apiPlatforms = FetchPlatforms();
            List<Game> games = new List<Game>();
            IEnumerable<EmulatorMapping> enabledMappings = SettingsViewModel.Instance.Mappings?.Where(m => m.Enabled);
            string url = BuildROMUrl();

            if (enabledMappings == null || !enabledMappings.Any())
            {
                _plugin.Playnite.Notifications.Add(_plugin.Id.ToString(), "No emulators are configured or enabled in RomM settings. No games will be fetched.", NotificationType.Error);
                return games;
            }

            IList<RomMCollection> favoritCollections = _plugin.FetchFavorites();
            var favorites = favoritCollections.FirstOrDefault(c => c.IsFavorite)?.RomIds ?? new List<int>();

            var cleanups = new List<RomMCleanup>();
            var importedGameIds = new HashSet<string>();
            var importedPlatformIds = new HashSet<int>();

            // Pull ROM data for each enabled mapping and add the games to playnite
            foreach (var mapping in enabledMappings)
            {
                if (args.CancelToken.IsCancellationRequested)
                    break;

                // A mapping with no emulator/profile is genuinely unconfigured — skip quietly.
                if (!mapping.HasEmulatorProfile)
                {
                    Logger.Warn($"[Import Controller] Emulator {mapping.MappingId} is misconfigured, skipping.");
                    continue;
                }

                // No RomM platform selected. This is the common state right after upgrading from a
                // pre-0.6 version, where the old platform mapping is dropped and no RomM platform id
                // is carried over. Give the user an actionable message instead of a cryptic
                // "-1 not found". The <= 0 check covers both the unset RomMPlatformId (-1) and the
                // empty default RomMPlatform (Id 0).
                if (!mapping.HasRomMPlatform)
                {
                    var name = !string.IsNullOrWhiteSpace(mapping.MappingName)
                        ? mapping.MappingName
                        : (mapping.Emulator?.Name ?? "a mapping");
                    // Stable per-mapping id so repeated imports dedupe instead of stacking.
                    _plugin.Playnite.Notifications.Add(
                        $"{_plugin.Id}-platform-unset-{mapping.MappingId}",
                        $"The RomM platform for \"{name}\" is not set. This can happen after upgrading the plugin. " +
                        "Open RomM settings, select the emulator mapping, choose its RomM platform, then run Update Game Library again.",
                        NotificationType.Error);
                    continue;
                }

                RomMPlatform apiPlatform = apiPlatforms.FirstOrDefault(p => p.Id == mapping.RomMPlatformId);
                if (apiPlatform == null)
                {
                    _plugin.Playnite.Notifications.Add(_plugin.Id.ToString(), $"Platform {mapping.RomMPlatform.PlayniteName} with ID {mapping.RomMPlatformId} not found in RomM, skipping.", NotificationType.Error);
                    continue;
                }

                // Pull data from server
                // Could be made async, but when testing (4.7.0) found a performance degradation
                var romMROMs = DownloadROMData(args, url, apiPlatform);
                if(romMROMs == null)
                {
                    Logger.Warn($"[Import Controller] Failed to get ROMs for {apiPlatform.Name}.");
                    continue;
                }
                Logger.Info($"[Import Controller] Finished parsing response for {apiPlatform.Name}.");

                // Import games for the current mapping.
                // ProcessData mutates the Playnite database (ImportGame/Update/Remove), which is not
                // thread-safe, so each mapping is processed sequentially to avoid races/DependencySource
                // errors. The expensive network fetch above already ran synchronously.
                RomMImport newImport = new RomMImport(_plugin, args, mapping, romMROMs, favorites);
                games.AddRange(newImport.ProcessData(importedGameIds));
                importedPlatformIds.Add(mapping.RomMPlatformId);
                cleanups.Add(new RomMCleanup(_plugin, args, mapping, newImport.PlatformIds));
            }

            if (!_plugin.Settings.KeepDeletedGames)
            {
                using (_plugin.Playnite.Database.BufferedUpdate())
                {
                    foreach (var cleanup in cleanups)
                        cleanup.RemoveMissingGames(importedGameIds, importedPlatformIds);
                }
            }

            return games;
        }

        private static async Task<HttpResponseMessage> GetAsyncWithParams(string baseUrl, NameValueCollection queryParams, CancellationToken ct)
        {
            var uriBuilder = new UriBuilder(baseUrl);
            var query = HttpUtility.ParseQueryString(uriBuilder.Query);

            foreach (string key in queryParams)
            {
                query[key] = queryParams[key];
            }

            uriBuilder.Query = query.ToString();

            return await RomMRetry.SendAsync(
                token => HttpClientSingleton.Instance.GetAsync(uriBuilder.Uri, token), RomMRetry.DefaultDelays, ct).ConfigureAwait(false);
        }

        private string BuildROMUrl()
        {
            string baseUrl = _plugin.CombineUrl(_plugin.Settings.RomMHost, "api/roms");
            return RomMRomQuery.Build(baseUrl, _plugin.Settings.SkipMissingFiles, _plugin.Settings.ExcludeGenres);
        }
        private IList<RomMPlatform> FetchPlatforms()
        {
            string apiPlatformsUrl = _plugin.CombineUrl(_plugin.Settings.RomMHost, "api/platforms");
            try
            {
                HttpResponseMessage response = HttpClientSingleton.Instance.GetAsync(apiPlatformsUrl).GetAwaiter().GetResult();
                response.EnsureSuccessStatusCode();

                string body = response.Content.ReadAsStringAsync().GetAwaiter().GetResult();
                return JsonConvert.DeserializeObject<List<RomMPlatform>>(body);
            }
            catch (HttpRequestException e)
            {
                Logger.Error($"[Import Controller] Request exception: {e.Message}");
                return new List<RomMPlatform>();
            }
        }
        
        // Every ROM on the platform, or null when the list could not be fetched in full. A partial list
        // must never reach the importer: it removes the games it was not given.
        private List<RomMRom> DownloadROMData(LibraryImportGamesArgs args, string url, RomMPlatform platform)
        {
            Logger.Info($"[Import Controller] Starting to fetch games for {platform.Name}.");

            const int pageSize = 50;
            int batch = 0;
            try
            {
                return RomMRomPager.FetchAll(offset =>
                {
                    batch = offset / pageSize + 1;
                    return FetchROMPage(args, url, platform, offset, pageSize);
                }, pageSize, args.CancelToken);
            }
            catch (HttpRequestException e)
            {
                Logger.Error(e, $"[Import Controller] Failed to fetch batch {batch} for {platform.Name}.");
                _plugin.Playnite.Notifications.Add(
                    $"{_plugin.Id}-fetch-failed-{platform.Id}",
                    $"Could not fetch all {platform.PlayniteName} games from RomM, so the platform was skipped: {e.Message}",
                    NotificationType.Error);
                return null;
            }
            catch (OperationCanceledException)
            {
                Logger.Info($"[Import Controller] Import cancelled while fetching games for {platform.Name}.");
                return null;
            }
        }

        private List<RomMRom> FetchROMPage(LibraryImportGamesArgs args, string url, RomMPlatform platform, int offset, int pageSize)
        {
            int batch = offset / pageSize + 1;
            NameValueCollection queryParams = new NameValueCollection
                {
                    { "platform_ids", platform.Id.ToString() },
                    { "genres_logic", "none" },
                    { "order_by", "name" },
                    { "order_dir", "asc" },
                    { "with_files", "true" },
                    { "with_siblings", "true" },
                    { "limit", pageSize.ToString() },
                    { "offset", offset.ToString() },
                };

            HttpResponseMessage response = GetAsyncWithParams(url, queryParams, args.CancelToken).GetAwaiter().GetResult();

            Logger.Info($"[Import Controller] Parsing response for {platform.Name} batch {batch}.");

            Stream body = response.Content.ReadAsStreamAsync().GetAwaiter().GetResult();
            using (StreamReader reader = new StreamReader(body))
            {
                var jsonResponse = JObject.Parse(reader.ReadToEnd());
                var roms = jsonResponse["items"].ToObject<List<RomMRom>>();
                Logger.Info($"[Import Controller] Parsed {roms.Count} roms for batch {batch}.");
                return roms;
            }
        }
    }

}
