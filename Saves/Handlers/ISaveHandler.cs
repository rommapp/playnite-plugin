using Playnite.SDK;
using Playnite.SDK.Models;

namespace RomM.Saves.Handlers
{
    /// <summary>
    /// Knows where one emulator keeps its saves. Handlers own everything platform-specific --
    /// reading the emulator's own configuration, working out the path, deciding whether the save
    /// is a file or a directory -- so <see cref="SaveSyncService"/> can stay about negotiate,
    /// upload and download.
    ///
    /// Adding an emulator is a new handler plus one line in <see cref="SaveHandlerRegistry"/>.
    /// </summary>
    internal interface ISaveHandler
    {
        /// <summary>The tag saves are filed under on the server, e.g. "retroarch".</summary>
        string EmulatorTag { get; }

        /// <summary>Whether this handler is the one that knows the given emulator.</summary>
        bool CanHandle(Emulator emulator);

        /// <summary>
        /// Locates the game's save, or null when this handler cannot work out a path -- an
        /// unreadable configuration, a layout it does not recognise. Returning null skips the game
        /// rather than failing the sync.
        /// </summary>
        SaveTarget ResolveTarget(SaveTargetRequest request);
    }

    /// <summary>
    /// Everything a handler needs to locate a save, gathered by the service so handlers stay free
    /// of Playnite lookups and stay unit-testable.
    /// </summary>
    internal class SaveTargetRequest
    {
        public Game Game { get; set; }

        /// <summary>
        /// Where the emulator is installed, as a real path: a portable Playnite stores
        /// Emulator.InstallDir as "{PlayniteDir}\...", which no filesystem call resolves. The
        /// unexpanded form is deliberately not on this request, so a handler cannot reach for it.
        /// </summary>
        public string EmulatorInstallDir { get; set; }

        /// <summary>
        /// The profile the game launches with, when one is set. Carries the detail that decides
        /// where some emulators file a save — for RetroArch, which core is running.
        /// </summary>
        public EmulatorProfile Profile { get; set; }

        /// <summary>The ROM's path with Playnite's variables already expanded.</summary>
        public string ContentPath { get; set; }

        public ILogger Logger { get; set; }

        /// <summary>
        /// Set by a handler that recognised the emulator but cannot sync this save for a reason the
        /// user can act on, such as a core option that sends the game to a different file or a folder
        /// the emulator has not created yet. The service shows it instead of the generic "could not
        /// work out where the saves are".
        /// </summary>
        public string FailureReason { get; set; }
    }
}
