using Newtonsoft.Json;
using Playnite.SDK;
using Playnite.SDK.Models;
using Playnite.SDK.Plugins;
using RomM.Models.RomM.Rom;
using RomM.Settings;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace RomM.Games
{
    internal class RomMImport
    {
        private readonly RomM _plugin;
        LibraryImportGamesArgs _args;
        EmulatorMapping _mapping;
        List<RomMRom> _ROMs;
        Dictionary<int, RomMRom> _romById;
        // Snapshots of this plugin's games, indexed so the per-ROM lookups are O(1) instead of a
        // full Database.Games scan each. Kept in sync as games are migrated/removed during import.
        Dictionary<string, Game> _existingGames;       // keyed by new-format "romMId:sha1" GameId
        Dictionary<string, Game> _existingGamesBySha1; // keyed by sha1
        Dictionary<int, Game> _existingGamesByRomMId;  // keyed by romMId; see UpdatedChangedHash
        Dictionary<string, Game> _legacyGames;         // unmigrated "!0..." games, keyed by GameId
        Dictionary<string, Guid> _completionStatusMap;
        List<int> _favourites;
        // Two enabled mappings on one platform both walk the same ROMs, and each pass would repoint
        // the play actions the other just wrote. Neither is more right than the other, so when that
        // is the setup the actions are left exactly as they are.
        bool _platformHasRivalMapping;
        // The emulator and profile this import writes onto play actions.
        readonly AppliedPlayAction _mapped;
        // The Playnite platform this mapping's games are filed under.
        readonly MetadataProperty _platformProperty;
        readonly Platform _platform;
        // The platform earlier versions created from RomM's name for it ("Wii" beside Playnite's
        // "Nintendo Wii"). Null when there is none; its games are moved to _platform.
        readonly Platform _outdatedPlatform;

        /// <summary>Every Playnite platform this mapping's games may be on.</summary>
        public List<Guid> PlatformIds => new[] { _platform, _outdatedPlatform }.Where(p => p != null).Select(p => p.Id).ToList();

        public RomMImport(RomM plugin, LibraryImportGamesArgs args, EmulatorMapping mapping, List<RomMRom> roms, List<int> favourites)
        {
            _plugin = plugin;
            _args = args;
            _mapping = mapping;
            _ROMs = roms;

            // Index ROMs by id once so sibling lookups are O(1) instead of List.Find per sibling per ROM.
            _romById = new Dictionary<int, RomMRom>();
            foreach (var rom in roms)
                _romById[rom.Id] = rom;

            // Index the existing library once so the per-ROM "already imported?" / migration lookups
            // don't each scan the whole Games collection.
            _existingGames = new Dictionary<string, Game>();
            _existingGamesBySha1 = new Dictionary<string, Game>();
            _existingGamesByRomMId = new Dictionary<int, Game>();
            _legacyGames = new Dictionary<string, Game>();
            foreach (var g in plugin.Playnite.Database.Games)
            {
                if (g.PluginId != plugin.Id || g.GameId == null)
                    continue;

                if (RomMGameId.TryParse(g.GameId, out int romMId, out string sha1))
                {
                    _existingGames[g.GameId] = g;
                    _existingGamesByRomMId[romMId] = g;
                    _existingGamesBySha1[sha1] = g;
                }
                else
                {
                    _legacyGames[g.GameId] = g;
                }
            }

            _completionStatusMap = plugin.Playnite.Database.CompletionStatuses.ToDictionary(cs => cs.Name, cs => cs.Id);
            _favourites = favourites;

            // Only mappings the import controller will actually run count: one it skips as
            // misconfigured writes nothing, so it cannot fight this one over the actions.
            _platformHasRivalMapping = plugin.Settings?.HasRivalMapping(mapping) == true;

            _mapped = new AppliedPlayAction(mapping.EmulatorId, mapping.EmulatorProfileId);

            var platforms = plugin.Playnite.Database.Platforms;
            _platformProperty = RomMPlatformMatcher.ToProperty(mapping.RomMPlatform, plugin.Playnite.Emulation.Platforms);
            _platform = platforms.Add(_platformProperty);
            _outdatedPlatform = platforms.FirstOrDefault(p =>
                p.Id != _platform.Id && string.IsNullOrEmpty(p.SpecificationId) &&
                p.Name == mapping.RomMPlatform.PlayniteName);
        }

        // Builds the per-ROM download descriptor via the shared factory (see RomMRevisionFactory).
        private RomMRevision BuildRevision(RomMRom rom)
            => RomMRevisionFactory.Build(rom, _plugin.Settings.RomMHost);

        // Main library import functions
        // importedGameIds collects the id of every ROM seen, for RomMCleanup.
        public List<Game> ProcessData(HashSet<string> importedGameIds)
        {
            var games = new List<Game>();

            // Batch the add/update/remove writes so Playnite raises a single update pass instead of
            // per-item churn for the whole platform.
            using (_plugin.Playnite.Database.BufferedUpdate())
            {
                foreach (var ROM in _ROMs)
                {
                    if (_args.CancelToken.IsCancellationRequested)
                        break;

                    // RomM 4.9+ can omit these fields entirely; normalise so the rest of the importer
                    // never has to null-check (mirrors the hardening done in #107).
                    ROM.Normalize();

                    // Some newer platforms don't get a hash value so we synthesise a stable one.
                    if (string.IsNullOrEmpty(ROM.SHA1))
                    {
                        ROM.SHA1 = RomMHash.FallbackSha1Hex(ROM.Id, ROM.FileNameNoExt);
                    }

                    // Skip game import if the ROM is part of the exclusion list
                    if (_plugin.Playnite.Database.ImportExclusions[Playnite.ImportExclusionItem.GetId($"{ROM.Id}:{ROM.SHA1}", _plugin.Id)] != null)
                    {
                        _plugin.Logger.Warn($"[Importer] Excluding {ROM.Name} from import.");
                        continue;
                    }

                    // Skip if ROM has no filename
                    if (string.IsNullOrEmpty(ROM.FileName))
                    {
                        _plugin.Playnite.Notifications.Add(new NotificationMessage(_plugin.Id.ToString(), $"Filename for ROM ID: {ROM.Id} doesn't exist!\nDoes ROM exist on the servers filesystem?", NotificationType.Error));
                        continue;
                    }

                    // Fail-safe in case none of these are set to true
                    if (!ROM.HasSimpleSingleFile & !ROM.HasNestedSingleFile & !ROM.HasMultipleFiles)
                        ROM.HasMultipleFiles = true;

                    // Migrate old RomMGameInfo id to new romMId:SHA1 id (no-op once everything's migrated)
                    string gameID = $"{ROM.Id}:{ROM.SHA1}";
                    UpdatedOldGameID(ROM);
                    UpdatedChangedHash(ROM, out var rekeyed);

                    // Merging revisions: drop the games for siblings we're folding into the main entry.
                    if (_plugin.Settings.MergeRevisions && ROM.Siblings?.Count > 0)
                    {
                        if (CheckForMainSibling(ROM) == MainSibling.Other || ROM.Processed)
                        {
                            RemoveExistingGame(gameID);
                            continue;
                        }
                    }

                    // What the sidecar held before this import overwrites it: the record of the
                    // play action the plugin last wrote, which decides whether that action is
                    // still ours to repoint at the mapping's current emulator.
                    var previous = RomMGameData.LoadBySha1(_plugin.ROMDataPath, ROM.SHA1, _plugin.Logger,
                                                          out string previousJson, ROM.Name);
                    // The file under the new hash can be another ROM's, so a re-keyed game's own record wins.
                    previous = rekeyed ?? previous;

                    // Skip full import if ROM has already been imported
                    Guid statusID = Guid.Empty;
                    if (_existingGames.TryGetValue(gameID, out var existingGame))
                    {
                        bool changed = RefreshPlayAction(existingGame, previous, out var applied);
                        changed |= MoveToCurrentPlatform(existingGame);

                        // Sync user data
                        if (_plugin.Settings.KeepRomMSynced)
                        {
                            statusID = DetermineCompletionStatus(ROM);
                            existingGame.Favorite = _favourites.Exists(f => f == ROM.Id);
                            if (statusID != Guid.Empty)
                                existingGame.CompletionStatusId = statusID;
                            changed = true;
                        }

                        if (changed)
                            SaveOwnWrite(existingGame);

                        // Save Game ROM data to file
                        SaveGameData(ROM, previous, previousJson, applied);
                        importedGameIds.Add(gameID);
                        continue;
                    }

                    // If keep deleted games is enabled and a deleted game gets re-added back to the
                    // server under a new romMId, update the existing playnite entry instead.
                    if (_plugin.Settings.KeepDeletedGames && UpdatedDeletedGame(ROM, out var adoptedGame))
                    {
                        // The adopted entry is an existing game re-keyed under the new id, so its
                        // action is refreshed on the same terms as any other existing game's.
                        bool changed = RefreshPlayAction(adoptedGame, previous, out var applied);
                        changed |= MoveToCurrentPlatform(adoptedGame);
                        if (changed)
                            SaveOwnWrite(adoptedGame);

                        SaveGameData(ROM, previous, previousJson, applied);
                        importedGameIds.Add(gameID);
                        continue;
                    }

                    // A new game gets the mapping's emulator outright, below.
                    SaveGameData(ROM, previous, previousJson, _mapped);

                    var importedGame = ImportGame(ROM, statusID);
                    if (importedGame != null)
                    {
                        games.Add(importedGame);
                        importedGameIds.Add(gameID);
                    }
                    else
                    {
                        _plugin.Logger.Error($"[Importer] Failed to import RomM GameID: {ROM.Id}");
                    }
                }

                _plugin.Logger.Info($"[Importer] Finished adding new games for {_mapping.RomMPlatform.PlayniteName}");
            }

            return games;
        }

        private Game ImportGame(RomMRom ROM, Guid StatusID)
        {
            var rootInstallDir = _plugin.Playnite.Paths.IsPortable
                        ? _mapping.DestinationPathResolved.Replace(_plugin.Playnite.Paths.ApplicationPath, ExpandableVariables.PlayniteDirectory)
                        : _mapping.DestinationPathResolved;

            // Paths must be derived from the actual ROM file (what RomMInstallController downloads),
            // not the display Name. Using Name drops the extension and can include characters that
            // don't match the installed file, breaking IsInstalled detection and the play path.
            //
            // The factory already resolved which file that is, so the install path and the download
            // descriptor cannot drift apart: for a folder download it is the primary file inside the
            // ROM's folder (FileName there is the folder / archive base, not a real file), and for a
            // single-file download it is the downloaded file itself.
            var baseRevision = BuildRevision(ROM);
            var folderName = baseRevision?.FolderName;
            var playableFile = baseRevision?.PlayableFile;
            // With no file list, fs_name still beats the extensionless display Name.
            var fileName = !string.IsNullOrEmpty(playableFile) ? playableFile
                : !string.IsNullOrEmpty(ROM.FileName) ? ROM.FileName
                : ROM.Name;
            // Skip the ROM rather than letting the throw from RomMInstallPaths abort the whole platform.
            if (!RomMInstallPaths.IsContained(folderName) || !RomMInstallPaths.IsContained(fileName))
            {
                _plugin.Logger.Error($"[Importer] RomM ID {ROM.Id} has a path outside the install root: {folderName} / {fileName}");
                return null;
            }

            // A ROM fetched as a whole folder keeps a folder of its own even under install flat, so
            // the extras it carries are not scattered across the platform folder.
            var flatLayout = RomMInstallPaths.UsesFlatLayout(
                _mapping.InstallFlat,
                RomMInstallPaths.IsSingleRomInFolder(
                    baseRevision?.DownloadAsArchive ?? false,
                    baseRevision?.HasMultipleFiles ?? false));

            var gameInstallDir = flatLayout ? rootInstallDir : RomMInstallPaths.InstallDir(rootInstallDir, folderName, fileName);
            var pathToGame = flatLayout ? $"{rootInstallDir}\\{fileName}" : RomMInstallPaths.GamePath(rootInstallDir, folderName, fileName);

            var status = _plugin.Playnite.Database.CompletionStatuses.Get(StatusID);
            var completionStatusProperty = status != null ? new MetadataNameProperty(status.Name) : null;

            var metadata = RomMMetadataMapper.BuildBaseMetadata(ROM, _plugin.Settings.RomMHost, _plugin.Playnite.ApplicationSettings.AgeRatingOrgPriority.ToString(), _plugin.Settings.ImportCollectionsAsCategories);

            metadata.Source = _plugin.Source;
            metadata.GameId = $"{ROM.Id}:{ROM.SHA1}";
            metadata.Platforms = new HashSet<MetadataProperty> { _platformProperty };
            metadata.Favorite = _favourites.Exists(f => f == ROM.Id);
            metadata.CompletionStatus = completionStatusProperty;
            metadata.Roms = new List<GameRom> { new GameRom(ROM.FileNameNoExt, pathToGame) };
            metadata.InstallDirectory = gameInstallDir;
            metadata.IsInstalled = File.Exists(pathToGame);
            metadata.InstallSize = ROM.FileSizeBytes;
            metadata.GameActions = new List<GameAction>
            {
                RomMPlayAction.Build(_mapping.Emulator.Name, _mapped.EmulatorId, _mapped.ProfileId),
                new GameAction
                {
                    Type = GameActionType.URL,
                    Name = "View in RomM",
                    Path = _plugin.CombineUrl(_plugin.Settings.RomMHost, $"rom/{ROM.Id}"),
                    IsPlayAction = false
                }
            };


            // Import new game
            Game game = _plugin.Playnite.Database.ImportGame(metadata, _plugin);

            if (ROM.HasManual && !string.IsNullOrEmpty(ROM.ManualPath))
            {
                game.Manual = $"{_plugin.Settings.RomMHost}/assets/romm/resources/{ROM.ManualPath}";
                // ImportGame returns a persisted entity; the manual is set afterwards so it has to be saved explicitly.
                _plugin.Playnite.Database.Games.Update(game);
            }

            return game;
        }

        // Removes the playnite game for the given id (if present) and keeps the indexes consistent.
        private void RemoveExistingGame(string gameID)
        {
            if (_existingGames.TryGetValue(gameID, out var existing))
            {
                _plugin.Playnite.Database.Games.Remove(existing.Id);
                _existingGames.Remove(gameID);
                if (RomMGameId.TryParse(gameID, out int _, out string sha1))
                    _existingGamesBySha1.Remove(sha1);
            }
        }

        private bool UpdatedOldGameID(RomMRom ROM)
        {
            // Nothing to migrate once every legacy "!0..." game is gone (the common case), so skip the
            // protobuf id reconstruction entirely.
            if (_legacyGames.Count == 0)
                return false;

            if (ROM.Files.Count == 0)
            {
                _plugin.Logger.Warn($"[Importer] Rom {ROM.Id} has no files, skipping check for updating game id.");
                return false;
            }

            var singleRomFile = ROM.Files.Where(f => (f.FullPath ?? string.Empty).Count(c => c == '/') <= 3).FirstOrDefault();
            var filename = ROM.HasMultipleFiles ? Path.GetFileName(ROM.FileName) : Path.GetFileName(singleRomFile?.FileName);
            if (string.IsNullOrWhiteSpace(filename))
            {
                _plugin.Logger.Warn($"[Importer] Rom {ROM.Id} returned empty/invalid filename, skipping check for updating game id.");
                return false;
            }
            var info = new RomMGameInfo
            {
                MappingId = _mapping.MappingId,
                FileName = filename,
                DownloadUrl = _plugin.CombineUrl(_plugin.Settings.RomMHost, $"api/roms/{ROM.Id}/content/{filename}"),
                HasMultipleFiles = ROM.HasMultipleFiles
            };

            var legacyId = info.AsGameId();
            if (_legacyGames.TryGetValue(legacyId, out var oldgame))
            {
                var newId = $"{ROM.Id}:{ROM.SHA1}";
                oldgame.GameId = newId;
                oldgame.PlatformIds = new List<Guid> { _platform.Id };
                _plugin.Playnite.Database.Games.Update(oldgame);

                // Keep indexes consistent so the already-imported check finds the just-migrated game.
                _legacyGames.Remove(legacyId);
                _existingGames[newId] = oldgame;
                _existingGamesBySha1[ROM.SHA1] = oldgame;
                return true;
            }

            return false;
        }

        // The ROM's files changed on the server (a version added to its folder, a patched dump), which
        // changes its hash and so its game id. Re-keys the existing game, keeping its play time and
        // customisations, rather than letting it be imported again as a new one.
        // sidecar is what the last import recorded for that game, or null.
        private bool UpdatedChangedHash(RomMRom ROM, out RomMRomLocal sidecar)
        {
            sidecar = null;
            var newId = $"{ROM.Id}:{ROM.SHA1}";
            if (_existingGames.ContainsKey(newId) || !_existingGamesByRomMId.TryGetValue(ROM.Id, out var game))
                return false;

            // The game may have been re-keyed to another ROM earlier in this import.
            var oldId = game.GameId;
            if (!RomMGameId.TryParse(oldId, out int romMId, out string oldSha1) || romMId != ROM.Id)
                return false;

            var recorded = RomMGameData.LoadBySha1(_plugin.ROMDataPath, oldSha1, _plugin.Logger, out _, game.Name);
            if (!RomMRomIdentity.IsSameRom(ROM, recorded, game.Name))
                return false;
            sidecar = recorded;

            // The sidecar is named after the hash, so it moves along; an identical ROM elsewhere in
            // the library still reads the old one.
            bool oldSha1InUse = _existingGames.Values.Any(g =>
                g != game && RomMGameId.TryParse(g.GameId, out int _, out string sha1) && sha1 == oldSha1);
            RomMGameData.Rekey(_plugin.ROMDataPath, oldSha1, ROM.SHA1, oldSha1InUse, _plugin.Logger);

            game.GameId = newId;
            _plugin.Playnite.Database.Games.Update(game);
            _plugin.Logger.Info($"[Importer] {game.Name} changed on the server, updated its id from {oldId} to {newId}.");

            _existingGames.Remove(oldId);
            _existingGames[newId] = game;
            if (_existingGamesBySha1.TryGetValue(oldSha1, out var bySha1) && bySha1 == game)
                _existingGamesBySha1.Remove(oldSha1);
            _existingGamesBySha1[ROM.SHA1] = game;
            return true;
        }

        private bool UpdatedDeletedGame(RomMRom ROM, out Game adopted)
        {
            // A game with the same SHA1 but a different romMId means RomM deleted and re-added it; adopt
            // the existing entry under the new id.
            if (_existingGamesBySha1.TryGetValue(ROM.SHA1, out var oldgame))
            {
                var oldId = oldgame.GameId;
                var newId = $"{ROM.Id}:{ROM.SHA1}";
                oldgame.GameId = newId;
                _plugin.Playnite.Database.Games.Update(oldgame);

                _existingGames.Remove(oldId);
                _existingGames[newId] = oldgame;
                adopted = oldgame;
                return true;
            }

            adopted = null;
            return false;
        }

        // Moves a game imported by an earlier version off _outdatedPlatform; returns whether it was on
        // it. A platform the user picked for the game themselves is left alone.
        private bool MoveToCurrentPlatform(Game game)
        {
            if (_outdatedPlatform == null || game.PlatformIds?.Contains(_outdatedPlatform.Id) != true)
                return false;

            game.PlatformIds = game.PlatformIds
                .Select(id => id == _outdatedPlatform.Id ? _platform.Id : id)
                .Distinct()
                .ToList();
            return true;
        }

        private MainSibling CheckForMainSibling(RomMRom ROM)
            => RomMSiblings.ClassifyMain(ROM, _romById);

        private void SaveGameData(RomMRom ROM, RomMRomLocal previous, string previousJson, AppliedPlayAction applied)
        {
            RomMRomLocal toSave = new RomMRomLocal
            {
                Name = ROM.Name,
                SHA1 = ROM.SHA1,
                MappingID = _mapping.MappingId,
                RomMPlatformID = _mapping.RomMPlatformId,
                AppliedEmulatorID = applied.EmulatorId,
                AppliedEmulatorProfileID = applied.ProfileId,
                ROMVersions = new List<RomMRevision>()
            };

            // Save base ROM data
            var baseROM = BuildRevision(ROM);
            if (baseROM == null)
            {
                _plugin.Logger.Error("[Importer] Unable to save ROM data as there is no rom file!");
                return;
            }
            toSave.ROMVersions.Add(baseROM);

            // Save sibling data
            if (_plugin.Settings.MergeRevisions && ROM.Siblings?.Count > 0)
            {
                foreach (var sibling in ROM.Siblings)
                {
                    if (!_romById.TryGetValue(sibling.Id, out var siblingROM))
                        continue;

                    var saveSibling = BuildRevision(siblingROM);
                    if (saveSibling == null)
                    {
                        _plugin.Logger.Error("[Importer] Unable to save sibling ROM data as there is no rom file!");
                        continue;
                    }

                    siblingROM.Processed = true;
                    toSave.ROMVersions.Add(saveSibling);
                }
            }

            // Carry over the user's previously selected version and only rewrite when something changed.
            foreach (var revision in previous?.ROMVersions ?? new List<RomMRevision>())
            {
                var matchedRevision = toSave.ROMVersions.FirstOrDefault(x => x.Id == revision.Id);
                if (matchedRevision != null)
                    matchedRevision.IsSelected = revision.IsSelected;
            }

            string json = JsonConvert.SerializeObject(toSave);
            if (json != previousJson)
                RomMGameData.SaveJson(_plugin.ROMDataPath, ROM.SHA1, json);
        }

        // Saves a change the importer made to a game; OnItemUpdated must not echo it back to RomM.
        private void SaveOwnWrite(Game game)
        {
            _plugin.SuppressSync(game.Id);
            _plugin.Playnite.Database.Games.Update(game);
        }

        /// <summary>
        /// Brings an already-imported game's play action back in step with its mapping, and reports
        /// the action the sidecar should now record. Returns whether the action was changed; the
        /// caller saves the game, so a repoint and a user-data sync share one write.
        ///
        /// Existing games are otherwise skipped wholesale by the importer, so a mapping repointed
        /// at another emulator left every game it had imported launching -- and resolving its saves
        /// against -- the old one. Only an action the plugin still owns is rewritten; once the user
        /// has repointed it themselves it is theirs, and the sidecar keeps remembering what we last
        /// wrote so that stays true across imports.
        /// </summary>
        private bool RefreshPlayAction(Game game, RomMRomLocal previous, out AppliedPlayAction result)
        {
            result = new AppliedPlayAction(previous?.AppliedEmulatorID ?? Guid.Empty,
                                           previous?.AppliedEmulatorProfileID);
            var applied = result;

            // No action to keep in step.
            var action = RomMPlayAction.Find(game?.GameActions);
            if (action == null || _platformHasRivalMapping)
                return false;

            Func<string> actionEmulatorName = () =>
                _plugin.Playnite.Database.Emulators?.Get(action.EmulatorId)?.Name;

            // Already in step. It only becomes ours to record if it was ours before: a user who set
            // this emulator themselves and then pointed the mapping at the same one still owns it,
            // and must not have it repointed when the mapping moves on.
            if (RomMPlayAction.Matches(action, _mapped))
            {
                if (RomMPlayAction.IsUnedited(action, applied, actionEmulatorName))
                    result = _mapped;
                return false;
            }

            // A sidecar from before the plugin recorded what it applied leaves only the generated
            // name to go on, and that name records which emulator the importer chose, not which
            // profile. On the mapping's own emulator a different profile is as likely a core the
            // user picked for this one game as a mapping edit, so it is left alone.
            if (applied.EmulatorId == Guid.Empty && action.EmulatorId == _mapped.EmulatorId)
                return false;

            if (!RomMPlayAction.IsUnedited(action, applied, actionEmulatorName))
            {
                _plugin.Logger.Info($"[Importer] Leaving {game.Name}'s play action pointed at " +
                                    $"{actionEmulatorName() ?? "<Unknown>"}: it is no longer the one the plugin wrote.");
                return false;
            }

            RomMPlayAction.Apply(action, _mapping.Emulator.Name, _mapped.EmulatorId, _mapped.ProfileId);
            _plugin.Logger.Info($"[Importer] Repointed {game.Name}'s play action at {_mapping.Emulator.Name} " +
                                $"to follow the {_mapping.MappingName} mapping.");
            result = _mapped;
            return true;
        }

        private Guid DetermineCompletionStatus(RomMRom ROM)
        {
            string completionStatus = RomMCompletionStatus.ResolvePlayniteStatusName(ROM.RomUser);
            _completionStatusMap.TryGetValue(completionStatus, out var statusId);
            return statusId;
        }
    }
}
